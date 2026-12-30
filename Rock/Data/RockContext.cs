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
using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations.Schema;
#if NET
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Query.SqlExpressions;

using DbModelBuilder = Microsoft.EntityFrameworkCore.ModelBuilder;
#else
using System.Data.Entity;
using System.Data.Entity.Core.Objects;
using System.Data.Entity.ModelConfiguration.Conventions;
using System.Data.SqlClient;
#endif
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;

using Rock.Configuration;
using Rock.Model;

namespace Rock.Data
{
    /// <summary>
    /// Entity Framework Context
    /// </summary>
    public class RockContext : Rock.Data.DbContext
    {
        #region Properties

        /// <summary>
        /// Set during migrations to disable certain EF features when creating
        /// the model.
        /// </summary>
        internal static bool IsAddMigration { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether timing metrics should be captured.
        /// </summary>
        /// <value>
        ///   <c>true</c> if [metrics enabled]; otherwise, <c>false</c>.
        /// </value>
        public QueryMetricDetailLevel QueryMetricDetailLevel { get; set; } = QueryMetricDetailLevel.Off;

        /// <summary>
        /// Gets or sets the metric query count.
        /// </summary>
        /// <value>
        /// The query count.
        /// </value>
        public int QueryCount { get; set; } = 0;

        /// <summary>
        /// Gets or sets the metric details.
        /// </summary>
        /// <value>
        /// The metric details.
        /// </value>
        public List<QueryMetricDetail> QueryMetricDetails { get; private set; } = new List<QueryMetricDetail>();

        #endregion

        /// <summary>
        /// Initializes a new instance of the <see cref="RockContext"/> class.
        /// Use this if you need to specify a connection string other than the default
        /// </summary>
        /// <param name="nameOrConnectionString">Either the database name or a connection string.</param>
        public RockContext( string nameOrConnectionString )
            : base( nameOrConnectionString )
        {
        }

#if REVIEW_NETFRAMEWORK
        /// <summary>
        /// Initializes a new instance of a <see cref="RockContext"/> sub-class using the same <see cref="ObjectContext"/> as regular RockContext.
        /// This is for internal use by <see cref="RockContextReadOnly"/> and <see cref="RockContextAnalytics"/>. 
        /// </summary>
        /// <param name="objectContext">The object context.</param>
        /// <param name="dbContextOwnsObjectContext">if set to <c>true</c> [database context owns object context].</param>
        /// <inheritdoc />
        internal protected RockContext( ObjectContext objectContext, bool dbContextOwnsObjectContext ) :
            base( objectContext, dbContextOwnsObjectContext )
        {
        }
#endif

        /// <summary>
        /// Initializes a new instance of the <see cref="RockContext"/> class.
        /// </summary>
        public RockContext()
            : base( RockApp.Current.InitializationSettings.ConnectionString )
        {
        }

        /// <summary>
        /// Use SqlBulkInsert to quickly insert a large number records.
        /// NOTE: This bypasses the Rock and a bunch of the EF Framework and automatically commits the changes to the database
        /// </summary>
        /// <typeparam name="T"></typeparam>
        /// <param name="records">The records.</param>
        /// <param name="useSqlBulkCopy">if set to <c>true</c> [use SQL bulk copy].</param>
        public void BulkInsert<T>( IEnumerable<T> records, bool useSqlBulkCopy ) where T : class, IEntity
        {
            if ( useSqlBulkCopy )
            {
                this.BulkInsert( records );
            }
            else
            {
#if NETFRAMEWORK
                this.Configuration.ValidateOnSaveEnabled = false;
#else
                this.IsValidateOnSaveEnabled = false;
#endif
                this.Set<T>().AddRange( records );
                this.SaveChanges( true );
            }
        }

        /// <summary>
        /// Saves as usual, with history, workflows and save hooks, but without checking that every
        /// value of each changed record is one Rock would take today. An old value the change does not
        /// touch, such as an imported email address that is not valid, would otherwise refuse it.
        /// </summary>
        /// <returns>The number of records written.</returns>
        /// <remarks>
        /// The caller has checked what it changed itself. Rock's own check of every text on
        /// a changed record still runs, and refuses the save where the security settings turn it on.
        /// </remarks>
        internal int SaveChangesWithoutValidation()
        {
#if NETFRAMEWORK
            var wasValidated = this.Configuration.ValidateOnSaveEnabled;
            this.Configuration.ValidateOnSaveEnabled = false;
#else
            var wasValidated = this.IsValidateOnSaveEnabled;
            this.IsValidateOnSaveEnabled = false;
#endif

            try
            {
                return this.SaveChanges();
            }
            finally
            {
#if NETFRAMEWORK
                this.Configuration.ValidateOnSaveEnabled = wasValidated;
#else
                this.IsValidateOnSaveEnabled = wasValidated;
#endif
            }
        }

        /// <summary>
        /// What time it is on the database's clock, the one clock every server of a farm shares.
        /// </summary>
        /// <returns>The time, in UTC.</returns>
        internal virtual DateTimeOffset ReadDatabaseTime()
        {
            return new DateTimeOffset( DateTime.SpecifyKind( Database.SqlQuery<DateTime>( "SELECT SYSUTCDATETIME()" ).Single(), DateTimeKind.Utc ) );
        }

        /// <summary>
        /// Takes a lock on a name until the transaction this context is in ends, waiting for another
        /// caller, on any server, that holds it.
        /// </summary>
        /// <param name="name">What is locked, named alike by every caller that must take its turn.</param>
        /// <param name="wait">How long to wait for it.</param>
        /// <returns><c>true</c> when it is held.</returns>
        /// <remarks>
        /// It is SQL Server's own and the transaction's, rather than Rock's distributed lock, which an
        /// organization can switch off: then every caller would be granted it.
        /// </remarks>
        internal bool TryLock( string name, TimeSpan wait )
        {
            // 0 and 1 mean granted; a negative value means it was not in time, or an error.
            return Database.SqlQuery<int>(
                "DECLARE @Result int; EXEC @Result = sys.sp_getapplock @Resource = @p0, @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = @p1; SELECT @Result;",
                name,
                ( int ) wait.TotalMilliseconds ).Single() >= 0;
        }

        /// <summary>
        /// Runs an action while no other caller, on any server, runs one under the same name.
        /// </summary>
        /// <param name="name">What is locked, named alike by every caller that must take its turn.</param>
        /// <param name="wait">How long to wait for the turn.</param>
        /// <param name="action">The work, which reads what it decides by after its turn has come.</param>
        /// <exception cref="TimeoutException">The turn did not come in time, and the action was not run.</exception>
        /// <remarks>
        /// The lock ends with a transaction on a connection of its own. In this context's transaction it
        /// would hold back every save of the action until the end, and a workflow that saves the same
        /// record from its own connection would wait for ever. That connection comes from a pool of its
        /// own, as its application name differs: from Rock's ordinary pool, a crowd of holders would
        /// leave none for the saves they hold the lock for.
        /// </remarks>
        internal virtual void RunLocked( string name, TimeSpan wait, Action action )
        {
            var connection = new SqlConnectionStringBuilder( RockApp.Current.InitializationSettings.ConnectionString )
            {
                ApplicationName = "Rock Locks"
            };

            using ( var holder = new RockContext( connection.ConnectionString ) )
            {
                holder.WrapTransaction( () =>
                {
                    if ( !holder.TryLock( name, wait ) )
                    {
                        throw new TimeoutException( "Another change of the same kind did not finish in time." );
                    }

                    action();
                } );
            }
        }

        /// <summary>
        /// Locks one system setting until the transaction this context is in ends, and reads it from
        /// the database past the lock. Every other caller, on any server, waits for the same setting
        /// until then.
        /// </summary>
        /// <param name="key">The setting's key.</param>
        /// <returns>The setting, tracked by this context, or <c>null</c> where it was never stored.</returns>
        /// <remarks>
        /// Where there is no row to lock yet, a lock on its name stands in for it, so that two first
        /// writers do not each add one.
        /// </remarks>
        internal virtual Rock.Model.Attribute LockSystemSetting( string key )
        {
            var id = Database.SqlQuery<int?>( @"
DECLARE @Id INT = ( SELECT MIN( [Id] ) FROM [Attribute] WHERE [EntityTypeId] IS NULL AND [EntityTypeQualifierColumn] = @p0 AND [Key] = @p1 );

IF @Id IS NULL
BEGIN
    DECLARE @Resource NVARCHAR(255) = N'Rock system setting ' + @p1;
    DECLARE @Result INT;
    EXEC @Result = [sp_getapplock] @Resource = @Resource, @LockMode = 'Exclusive', @LockOwner = 'Transaction';
    IF @Result < 0
        THROW 50000, 'The system setting could not be locked.', 1;

    SET @Id = ( SELECT MIN( [Id] ) FROM [Attribute] WHERE [EntityTypeId] IS NULL AND [EntityTypeQualifierColumn] = @p0 AND [Key] = @p1 );
END

IF @Id IS NOT NULL
    SET @Id = ( SELECT [Id] FROM [Attribute] WITH ( UPDLOCK, ROWLOCK ) WHERE [Id] = @Id );

SELECT @Id;",
                Rock.Model.Attribute.SYSTEM_SETTING_QUALIFIER,
                key ).Single();

            if ( !id.HasValue )
            {
                return null;
            }

            var setting = new AttributeService( this ).Get( id.Value );

            // This context may have read it before the lock was held.
            Entry( setting ).Reload();

            return setting;
        }

#if NET
        /// <summary>
        /// The type the CHECKSUM argument is cast to, so it hashes the same way
        /// as the nvarchar(max) computed checksum columns.
        /// </summary>
        private static readonly Microsoft.EntityFrameworkCore.Storage.StringTypeMapping _checksumArgumentTypeMapping =
            new Microsoft.EntityFrameworkCore.Storage.StringTypeMapping( "nvarchar(max)", System.Data.DbType.String, unicode: true );
#endif

        /// <summary>
        /// This method is called when the context has been initialized, but
        /// before the model has been locked down and used to initialize the context.
        /// </summary>
        /// <param name="modelBuilder">The builder that defines the model for the context being created.</param>
        protected override void OnModelCreating( DbModelBuilder modelBuilder )
        {
#if NET
            base.OnModelCreating( modelBuilder );

            /*
                11/17/26 - CLAUDE

                EF6 always reads and writes entity values through the
                property getters and setters. EF Core by default writes a
                matching backing field (for example _storageEntityTypeId)
                directly, which skips any logic in the setter. That left
                BinaryFile.StorageProvider null on every BinaryFile loaded
                on Core, so file content and URLs did not work. A scan found
                527 hand-written backing fields, 13 of them with setter
                logic. PreferProperty makes EF Core use the property like
                EF6 does, and still uses the field for a member that has no
                setter. A member configured with its own access mode keeps it;
                navigations stay on Field, which the lazy-loading proxies set.

                Reason: Run property setters when loading entities, like EF6.
            */
            modelBuilder.UsePropertyAccessMode( Microsoft.EntityFrameworkCore.PropertyAccessMode.PreferProperty );

            modelBuilder.Entity<Person>()
                .HasOne( p => p.CreatedByPersonAlias )
                .WithMany()
                .HasForeignKey( p => p.CreatedByPersonAliasId );

            modelBuilder.Entity<Person>()
                .HasOne( p => p.ModifiedByPersonAlias )
                .WithMany()
                .HasForeignKey( p => p.ModifiedByPersonAliasId );

            /*
                11/16/26 - CLAUDE

                This loop used to also force every DateTime property to
                "datetime" with HasColumnType. That explicit setting overrode
                [Column( TypeName = "Date" )], and it missed entity types this
                filter does not find. The column type default is now set by
                ApplyDefaultDateTimeColumnType at the end of OnModelCreating.
                The loop still registers every entity type, which it always
                did, so the model keeps the same types.

                Reason: DateTime column types now match the EF6 model.
            */
            var entityTypes = Reflection.FindTypes( typeof( Rock.Data.IEntity ) )
                .Where( a => !a.Value.IsAbstract && ( a.Value.GetCustomAttribute<NotMappedAttribute>() == null ) && ( a.Value.GetCustomAttribute<System.Runtime.Serialization.DataContractAttribute>() != null ) )
                .OrderBy( a => a.Key ).Select( a => a.Value );
            foreach ( var entityType in entityTypes )
            {
                modelBuilder.Entity( entityType );
            }

            modelBuilder.HasDbFunction( typeof( Rock.StringExtensions ).GetMethod( "Left", BindingFlags.Static | BindingFlags.Public ) );

            /*
                11/17/26 - CLAUDE

                EF6 adds the SQL user defined functions in RockUdfHelper to
                its store model with the *StoreFunctionInjectionConvention
                classes. EF Core needs each one registered here. The
                [DbFunction( "CodeFirstDatabaseSchema", "name" )] attribute
                on those methods is the EF6 form; on Core it binds to EF Core's
                DbFunctionAttribute( name, schema ), which reads the two values
                the other way around, so the name and schema are set explicitly.

                Reason: Let LINQ queries call the Rock SQL functions on EF Core.
            */
            foreach ( var functionName in new[] { nameof( RockUdfHelper.ufnCrm_GetAddress ), nameof( RockUdfHelper.ufnGroup_GetGeofencingGroupNames ), nameof( RockUdfHelper.ufnCrm_GetSpousePersonIdFromPersonId ) } )
            {
                modelBuilder.HasDbFunction( typeof( RockUdfHelper ).GetMethod( functionName, BindingFlags.Static | BindingFlags.Public ) )
                    .HasName( functionName )
                    .HasSchema( "dbo" );
            }

            /*
                11/13/26 - CLAUDE

                CHECKSUM must produce the same value as the computed columns,
                which are defined as CHECKSUM([Value]) over nvarchar(max):

                - The argument is always CAST to nvarchar(max). EF Core writes a
                  null argument (literal or a parameter whose value is null) as
                  a bare NULL, and SQL Server rejects CHECKSUM(NULL) with error
                  8116. CHECKSUM(CAST(NULL AS nvarchar(max))) returns 2147483647,
                  which is what the computed column holds for NULL values, so a
                  Value == null query can still seek on the checksum index. The
                  cast is on the argument, not the column, so the index is
                  still usable. CHECKSUM hashes varchar and nvarchar
                  differently, which is why the parameter store type is pinned.
                  The cast itself uses its own nvarchar(max) mapping, not the
                  argument's: pinning the parameter store type only covers
                  parameters and literals, so an expression such as
                  Guid.ToString() (varchar(36)) was cast to varchar and never
                  matched the column (12/3/26, the matrix history lookup).
                - The result is non-nullable so EF Core does not add IS NULL
                  compensation terms that can defeat the index seek.
                - A custom SqlFunctionExpression with no schema is used, so it
                  is written as the built-in CHECKSUM and not [dbo].[CHECKSUM].

                Reason: Generate SQL that matches the indexed checksum columns.
            */
            var checksumFunction = modelBuilder.HasDbFunction( typeof( Rock.EFSqlFunctions ).GetMethod( nameof( EFSqlFunctions.Checksum ), BindingFlags.Static | BindingFlags.NonPublic ) )
                .HasTranslation( args =>
                {
                    var argument = args.First();
                    var castArgument = new SqlUnaryExpression( ExpressionType.Convert, argument, typeof( string ), _checksumArgumentTypeMapping );

                    return new SqlFunctionExpression( "CHECKSUM",
                        new[] { castArgument },
                        nullable: false,
                        argumentsPropagateNullability: new[] { false },
                        typeof( int ),
                        typeMapping: null );
                } );

            checksumFunction.HasParameter( "value" )
                .HasStoreType( "nvarchar(max)" );

            ContextHelper.ModelBuilder = modelBuilder;
#endif

            ContextHelper.AddConfigurations( modelBuilder );

            // Find all core models in the Rock DLL. When running under Add-Migration
            // this will throw a reflection exception for some reason.
            List<Type> coreEntityTypeList;
            try
            {
                coreEntityTypeList = typeof( IEntity ).Assembly
                    .DefinedTypes
                    .Select( t => t.AsType() )
                    .ToList();
            }
            catch ( ReflectionTypeLoadException ex )
            {
                // Get the types that could be loaded.
                coreEntityTypeList = ex.Types.Where( t => t != null ).ToList();
            }

            coreEntityTypeList = coreEntityTypeList
                .Where( t => t.GetInterfaces().Contains( typeof( IEntity ) )
                    && !t.IsAbstract
                    && t.GetCustomAttribute<NotMappedAttribute>() == null
                    && t.GetCustomAttribute<HasQueryableAttributesAttribute>() != null )
                .ToList();

            ConfigureEntityAttributes( modelBuilder, coreEntityTypeList );

            try
            {
                //// dynamically add plugin entities so that queryables can use a mixture of entities from different plugins and core
                //// from http://romiller.com/2012/03/26/dynamically-building-a-model-with-code-first/, but using the new RegisterEntityType in 6.1.3

#if REVIEW_NETFRAMEWORK
                // look for IRockStoreModelConvention classes
                var modelConventionList = Reflection.FindTypes( typeof( Rock.Data.IRockStoreModelConvention<System.Data.Entity.Core.Metadata.Edm.EdmModel> ) )
                    .Where( a => !a.Value.IsAbstract )
                    .OrderBy( a => a.Key ).Select( a => a.Value );

                foreach ( var modelConventionType in modelConventionList )
                {
                    var convention = ( IConvention ) Activator.CreateInstance( modelConventionType );
                    modelBuilder.Conventions.Add( convention );
                }
#endif

                // look for IRockEntity classes
                var pluginEntityTypeList = Reflection.FindTypes( typeof( Rock.Data.IRockEntity ) )
                    .Where( a => !a.Value.IsAbstract && ( a.Value.GetCustomAttribute<NotMappedAttribute>() == null ) && ( a.Value.GetCustomAttribute<System.Runtime.Serialization.DataContractAttribute>() != null ) )
                    .OrderBy( a => a.Key ).Select( a => a.Value );

                foreach ( var entityType in pluginEntityTypeList )
                {
                    try
                    {
#if REVIEW_NET
                        modelBuilder.Entity( entityType );
#else
                        modelBuilder.RegisterEntityType( entityType );
#endif
                    }
                    catch ( Exception ex )
                    {
                        ExceptionLogService.LogException( new Exception( $"Exception occurred when Registering Entity Type {entityType} to RockContext", ex ), null );
                    }
                }

                // add configurations that might be in plugin assemblies
                foreach ( var assembly in pluginEntityTypeList.Select( a => a.Assembly ).Distinct() )
                {
                    try
                    {
#if REVIEW_NET
                        ContextHelper.AddConfigurationsFromAssembly( modelBuilder, assembly );
#else
                        modelBuilder.Configurations.AddFromAssembly( assembly );
#endif
                    }
                    catch ( Exception ex )
                    {
                        ExceptionLogService.LogException( new Exception( $"Exception occurred when adding Plugin Entity Configurations from {assembly} to RockContext", ex ), null );
                    }
                }

                ConfigureEntityAttributes( modelBuilder, pluginEntityTypeList );
            }
            catch ( Exception ex )
            {
                ExceptionLogService.LogException( new Exception( "Exception occurred when adding Plugin Entities to RockContext", ex ), null );
            }

#if NET
            ContextHelper.FinalizeConfigurations( modelBuilder );
            ApplyDecimalPrecisionAttributes( modelBuilder );
            ApplyDefaultDateTimeColumnType( modelBuilder );
            ApplyDerivedPrincipalCascadeRule( modelBuilder );
            ContextHelper.ModelBuilder = null;
#endif
        }

#if NET
        /// <summary>
        /// Changes cascade delete to client side cascade delete for every
        /// relationship whose principal is a derived entity type mapped to
        /// its own table, such as <see cref="Rock.Model.LearningClass"/>.
        /// </summary>
        /// <param name="modelBuilder">The model builder, after all entities and configurations are added.</param>
        private static void ApplyDerivedPrincipalCascadeRule( DbModelBuilder modelBuilder )
        {
            /*
                11/17/26 - CLAUDE

                EF6 does not put ON DELETE CASCADE on a database foreign key
                whose principal is a derived type in a table-per-type
                hierarchy (LearningClass is a Group, LearningParticipant is a
                GroupMember). It still cascades the delete to tracked
                dependents in the context, and Rock's migrations created
                those foreign keys without cascade. EF Core's ClientCascade
                is that same behavior: tracked dependents are deleted and the
                database rule is NO ACTION. Runtime behavior does not change,
                since EF Core never relies on the database rule for tracked
                entities; this keeps the model honest about the schema.

                Reason: Match the EF6 cascade rules for derived principals.
            */
            var foreignKeys = modelBuilder.Model.GetEntityTypes()
                .SelectMany( e => e.GetDeclaredForeignKeys() )
                .Where( fk => fk.DeleteBehavior == DeleteBehavior.Cascade
                    && fk.PrincipalEntityType.BaseType != null
                    && fk.PrincipalEntityType.GetTableName() != fk.PrincipalEntityType.BaseType.GetTableName() )
                .ToList();

            foreach ( var foreignKey in foreignKeys )
            {
                foreignKey.DeleteBehavior = DeleteBehavior.ClientCascade;
            }
        }

        /// <summary>
        /// Sets the precision and scale of every decimal property that has a
        /// <see cref="DecimalPrecisionAttribute"/> and no precision or column
        /// type of its own.
        /// </summary>
        /// <param name="modelBuilder">The model builder, after all entities and configurations are added.</param>
        private static void ApplyDecimalPrecisionAttributes( DbModelBuilder modelBuilder )
        {
            /*
                11/17/26 - CLAUDE

                EF6 applies [DecimalPrecision] through the
                DecimalPrecisionAttributeConvention registered in
                ContextHelper.AddConfigurations, and every Rock migration
                created those columns with that precision. EF Core does not
                know the attribute, so without this it falls back to
                decimal(18,2) and rounds values such as
                AchievementAttempt.Progress, which is decimal(18,9). Like the
                EF6 convention, fluent configuration wins: properties that
                already have a precision or column type are skipped.

                Reason: Match the EF6 precision for [DecimalPrecision] properties.
            */
            var decimalProperties = modelBuilder.Model.GetEntityTypes()
                .SelectMany( e => e.GetDeclaredProperties() )
                .Where( p => p.PropertyInfo != null
                    && ( p.ClrType == typeof( decimal ) || p.ClrType == typeof( decimal? ) )
                    && p.GetPrecision() == null
                    && p.GetColumnType() == null );

            foreach ( var property in decimalProperties )
            {
                var attribute = property.PropertyInfo.GetCustomAttribute<DecimalPrecisionAttribute>();

                if ( attribute == null )
                {
                    continue;
                }

                property.SetPrecision( attribute.Precision );
                property.SetScale( attribute.Scale );
            }
        }

        /// <summary>
        /// Maps every <see cref="DateTime"/> property that has no column type
        /// of its own to the SQL Server <c>datetime</c> type.
        /// </summary>
        /// <param name="modelBuilder">The model builder, after all entities and configurations are added.</param>
        private static void ApplyDefaultDateTimeColumnType( DbModelBuilder modelBuilder )
        {
            /*
                11/16/26 - CLAUDE

                EF6 maps DateTime to "datetime" on SQL Server, and every Rock
                migration created the columns that way. EF Core defaults to
                "datetime2". This runs after every entity, plugin entity and
                configuration has been added, so it reaches every DateTime
                property, and it skips properties that already have a column
                type, such as those with [Column( TypeName = "Date" )].
                Pre-convention configuration (ConfigureConventions) was tried
                first, but it overrides [Column( TypeName )].

                Reason: Match the EF6 column types for DateTime properties.
            */
            var dateTimeProperties = modelBuilder.Model.GetEntityTypes()
                .SelectMany( e => e.GetDeclaredProperties() )
                .Where( p => ( p.ClrType == typeof( DateTime ) || p.ClrType == typeof( DateTime? ) ) && p.GetColumnType() == null );

            foreach ( var property in dateTimeProperties )
            {
                property.SetColumnType( "datetime" );
            }
        }
#endif

        /// <summary>
        /// Configures an entity for queryable attribute values in the database.
        /// This uses reflection to perform the EF navigation property
        /// configuration.
        /// </summary>
        /// <param name="modelBuilder">The database model builder.</param>
        /// <param name="entityTypes">The types that need to be configured.</param>
        private void ConfigureEntityAttributes( DbModelBuilder modelBuilder, IEnumerable<Type> entityTypes )
        {
#if NETFRAMEWORK
            var genericEntityMethod = modelBuilder.GetType().GetMethod( "Entity" );

            foreach ( var entityType in entityTypes )
            {
                try
                {
                    var hasQueryableAttributesAttribute = entityType
                        .GetCustomAttribute<HasQueryableAttributesAttribute>();

                    var entityTableName = entityType.GetCustomAttribute<TableAttribute>()?.Name;
                    var attributeValuesPropertyName = hasQueryableAttributesAttribute?.PropertyName;
                    var attributeValueType = hasQueryableAttributesAttribute?.AttributeValueType;
                    var entityAttributeValuesProperty = attributeValuesPropertyName != null
                        ? entityType.GetProperty( attributeValuesPropertyName )
                        : null;

                    if ( entityAttributeValuesProperty == null || entityTableName.IsNullOrWhiteSpace() || attributeValueType == null )
                    {
                        continue;
                    }

                    // First configure the real entity so that the EntityAttributeValues
                    // navigation property works.

                    // modelBuilder.Entity<entityType>()
                    var entityMethod = genericEntityMethod.MakeGenericMethod( entityType );
                    var entityTypeConfiguration = entityMethod.Invoke( modelBuilder, new object[0] );

                    // If we are running inside an Add-Migration call then mark
                    // all the queryable attribute value properties as not
                    // mapped so they do not get included in the migration.
                    if ( IsAddMigration )
                    {
                        // .Ignore( a => a.[[attributeValuesPropertyName]] )
                        var ignorePropertyType = typeof( ICollection<> ).MakeGenericType( attributeValueType );
                        var ignorePropertyAccessorType = typeof( Func<,> ).MakeGenericType( entityType, ignorePropertyType );
                        var ignorePropertyParameter = Expression.Parameter( entityType );
                        var ignorePropertyExpression = Expression.Lambda( Expression.Property( ignorePropertyParameter, entityAttributeValuesProperty ), ignorePropertyParameter );
                        var ignoreMethod = entityTypeConfiguration.GetType().GetMethod( "Ignore" ).MakeGenericMethod( ignorePropertyType );

                        ignoreMethod.Invoke( entityTypeConfiguration, new object[] { ignorePropertyExpression } );

                        continue;
                    }

                    // .HasMany( a => a.[[attributeValuesPropertyName]] )
                    var navigationPropertyParameter = Expression.Parameter( entityType );
                    var navigationPropertyExpression = Expression.Lambda( Expression.Property( navigationPropertyParameter, entityAttributeValuesProperty ), navigationPropertyParameter );
                    var hasManyMethod = entityTypeConfiguration.GetType().GetMethod( "HasMany" ).MakeGenericMethod( attributeValueType );
                    var manyNavigationPropertyConfiguration = hasManyMethod.Invoke( entityTypeConfiguration, new object[] { navigationPropertyExpression } );

                    // .WithRequired()
                    var withRequiredMethod = manyNavigationPropertyConfiguration.GetType().GetMethod( "WithRequired", new Type[0] );
                    var dependentNavigationPropertyConfiguration = withRequiredMethod.Invoke( manyNavigationPropertyConfiguration, new object[0] );

                    // .HasForeignKey( a => a.EntityId )
                    var foreignKeyPropertyType = typeof( int );
                    var foreignKeyPropertyAccessorType = typeof( Func<,> ).MakeGenericType( attributeValueType, typeof( int ) );
                    var foreignKeyParameter = Expression.Parameter( attributeValueType );
                    var foreignKeyExpression = Expression.Lambda( foreignKeyPropertyAccessorType, Expression.Property( foreignKeyParameter, "EntityId" ), foreignKeyParameter );
                    var foreignKeyMethod = dependentNavigationPropertyConfiguration.GetType().GetMethod( "HasForeignKey" ).MakeGenericMethod( foreignKeyPropertyType );
                    var cascadableNavigationPropertyConfiguration = ( System.Data.Entity.ModelConfiguration.Configuration.CascadableNavigationPropertyConfiguration ) foreignKeyMethod.Invoke( dependentNavigationPropertyConfiguration, new object[] { foreignKeyExpression } );

                    cascadableNavigationPropertyConfiguration.WillCascadeOnDelete( false );

                    // Now configure the entity attribute value type's table name.

                    // modelBuilder.Entity<[[attributeValueType]]>()
                    entityMethod = genericEntityMethod.MakeGenericMethod( attributeValueType );
                    entityTypeConfiguration = entityMethod.Invoke( modelBuilder, new object[0] );

                    // .ToTable( "name" )
                    var toTableMethod = entityTypeConfiguration.GetType().GetMethod( "ToTable", new[] { typeof( string ) } );
                    toTableMethod.Invoke( entityTypeConfiguration, new object[] { $"AttributeValue_{entityTableName}" } );
                }
                catch ( Exception ex )
                {
                    ExceptionLogService.LogException( new Exception( $"Exception occurred when configuring Entity Attributes for entity type {entityType.FullName}.", ex ), null );
                }
            }
#else
            /*
                11/17/26 - CLAUDE

                Same mapping as the EF6 code above. Without it EF Core still
                finds the XxxAttributeValues navigations by convention, but
                maps each XxxQueryableAttributeValue type to a table named
                after the type, which does not exist, so any query using the
                navigation fails with "Invalid object name". The types are
                mapped with ToView because AttributeValue_* are read-only
                views created at startup by InitializeQueryableAttributeValues.
                EF Core never creates migrations here, so the EF6
                IsAddMigration branch is not needed.

                Reason: Map the queryable attribute value views on EF Core.
            */
            foreach ( var entityType in entityTypes )
            {
                try
                {
                    var hasQueryableAttributesAttribute = entityType
                        .GetCustomAttribute<HasQueryableAttributesAttribute>();

                    var entityTableName = entityType.GetCustomAttribute<TableAttribute>()?.Name;
                    var attributeValuesPropertyName = hasQueryableAttributesAttribute?.PropertyName;
                    var attributeValueType = hasQueryableAttributesAttribute?.AttributeValueType;
                    var entityAttributeValuesProperty = attributeValuesPropertyName != null
                        ? entityType.GetProperty( attributeValuesPropertyName )
                        : null;

                    if ( entityAttributeValuesProperty == null || entityTableName.IsNullOrWhiteSpace() || attributeValueType == null )
                    {
                        continue;
                    }

                    modelBuilder.Entity( entityType )
                        .HasMany( attributeValueType, attributeValuesPropertyName )
                        .WithOne()
                        .HasForeignKey( nameof( QueryableAttributeValue.EntityId ) )
                        .IsRequired()
                        .OnDelete( DeleteBehavior.NoAction );

                    // ToTable( null ) removes the default table mapping that
                    // EF Core would otherwise keep next to the view for saves.
                    modelBuilder.Entity( attributeValueType )
                        .ToTable( ( string ) null )
                        .ToView( $"AttributeValue_{entityTableName}" );
                }
                catch ( Exception ex )
                {
                    ExceptionLogService.LogException( new Exception( $"Exception occurred when configuring Entity Attributes for entity type {entityType.FullName}.", ex ), null );
                }
            }
#endif
        }
    }

    /// <summary>
    /// Enum for determining the level of query metrics to capture.
    /// </summary>
    public enum QueryMetricDetailLevel
    {
        /// <summary>
        /// No metrics will be captured (default)
        /// </summary>
        Off = 0,

        /// <summary>
        /// Just the number of queries will be captured.
        /// </summary>
        Count = 1,

        /// <summary>
        /// All metrics will the captured (count and a copy of the SQL)
        /// </summary>
        Full = 2
    }

    /// <summary>
    /// POCO for storing metrics about the context
    /// </summary>
    public class QueryMetricDetail
    {
        /// <summary>
        /// Gets or sets the SQL.
        /// </summary>
        /// <value>
        /// The SQL.
        /// </value>
        public string Sql { get; set; }

        /// <summary>
        /// Gets or sets the duration in ticks (not fleas).
        /// </summary>
        /// <value>
        /// The duration.
        /// </value>
        public long Duration { get; set; }

        /// <summary>
        /// Gets or sets the server.
        /// </summary>
        /// <value>
        /// The server.
        /// </value>
        public string Server { get; set; }

        /// <summary>
        /// Gets or sets the database.
        /// </summary>
        /// <value>
        /// The database.
        /// </value>
        public string Database { get; set; }
    }

    /// <summary>
    ///
    /// </summary>
    public static class ContextHelper
    {
#if NET
        /*
            12/8/26 - CLAUDE

            EF Core builds a separate model for each context type
            (RockContext, RockContextReadOnly, RockContextAnalytics and any
            plugin subclass), and two of them can build at the same time.
            A single shared static would let one model's legacy
            configurations write into the other's builder, or find null
            after the other finished. OnModelCreating runs start to finish
            on one thread, so a thread static gives each build its own
            builder.

            Reason: Keep concurrent model builds from sharing one builder.
        */
        [ThreadStatic]
        private static ModelBuilder _modelBuilder;

        /// <summary>
        /// Gets or sets the model builder of the model being built on the
        /// current thread. The legacy <c>EntityTypeConfiguration</c> shim
        /// reads it in its constructor, so it is only set while
        /// <see cref="RockContext"/> is building its model.
        /// </summary>
        internal static ModelBuilder ModelBuilder
        {
            get => _modelBuilder;
            set => _modelBuilder = value;
        }
#endif

        /// <summary>
        /// Adds the configurations.
        /// </summary>
        /// <param name="modelBuilder">The model builder.</param>
        public static void AddConfigurations( DbModelBuilder modelBuilder )
        {
#if NET
            AddConfigurationsFromAssembly( modelBuilder, typeof( RockContext ).Assembly );
#else
            modelBuilder.Conventions.Add<DecimalPrecisionAttributeConvention>();
            modelBuilder.Conventions.Remove<PluralizingTableNameConvention>();
            modelBuilder.Configurations.AddFromAssembly( typeof( RockContext ).Assembly );
#endif
        }

#if NET
        /// <summary>
        /// Applies the entity configurations found in an assembly: EF Core
        /// <c>IEntityTypeConfiguration</c> classes, and the legacy EF6 style
        /// <c>EntityTypeConfiguration</c> classes, which configure
        /// <see cref="ModelBuilder"/> when they are created.
        /// </summary>
        /// <param name="modelBuilder">The model builder.</param>
        /// <param name="assembly">The assembly to search for configurations.</param>
        public static void AddConfigurationsFromAssembly( ModelBuilder modelBuilder, Assembly assembly )
        {
            modelBuilder.ApplyConfigurationsFromAssembly( assembly );

            // Add legacy configurations
            var types = assembly.GetTypes()
                .Where( t => !t.IsAbstract && t.BaseType != null )
                .Where( t => t.BaseType.IsGenericType && t.BaseType.GetGenericTypeDefinition() == typeof( System.Data.Entity.ModelConfiguration.EntityTypeConfiguration<> ) )
                .OrderBy( t => t.FullName )
                .ToList();

            foreach ( var type in types )
            {
                Activator.CreateInstance( type );
            }
        }

        /// <summary>
        /// Gives every entity type the table name EF6 would use with the
        /// pluralizing table name convention removed: the <c>[Table]</c>
        /// name, or else the class name. A table name set with a fluent
        /// <c>ToTable</c> call is kept.
        /// </summary>
        /// <param name="modelBuilder">The model builder.</param>
        public static void FinalizeConfigurations( ModelBuilder modelBuilder )
        {
            // Equivalent of .Remove<PluralizingTableNameconvention>()
            foreach ( var entityType in modelBuilder.Model.GetEntityTypes() )
            {
                /*
                    11/17/26 - CLAUDE

                    Entity types mapped only to a view, such as the queryable
                    attribute value types, must not get a table name or EF
                    Core maps them to a table that does not exist.

                    Reason: Keep view-only entity types off of tables.
                */
                if ( entityType.GetViewName() != null && entityType.GetTableName() == null )
                {
                    continue;
                }

                /*
                    12/8/26 - CLAUDE

                    A fluent ToTable call wins, as it does in EF6. Without a
                    [Table] attribute the fallback is the class name: in EF
                    Core, entityType.Name is the full type name (for example
                    Rock.Model.Foo), which would map a plugin entity without
                    [Table] to a table that does not exist. The schema is
                    stored separately, so a [Table] schema is not affected.

                    Reason: Match the EF6 table names for every entity type.
                */
                if ( ( ( IConventionEntityType ) entityType ).GetTableNameConfigurationSource() == ConfigurationSource.Explicit )
                {
                    continue;
                }

                var tableAttribute = entityType.ClrType.GetCustomAttribute<TableAttribute>();

                entityType.SetTableName( tableAttribute?.Name ?? entityType.ShortName() );
            }
        }
#endif
    }
}