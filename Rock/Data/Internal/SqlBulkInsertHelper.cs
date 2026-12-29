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
#if REVIEW_NET
using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;

using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Storage;

namespace Rock.Data.Internal
{
    /*
        11/18/26 - CLAUDE

        EF Core has no bulk insert. The BulkInsert extension method that was
        used on .NET Core comes from the ZZZ Projects Entity Framework
        Extensions library, which is a paid product with a monthly trial, and
        it stopped working when the trial expired. WebForms uses the free
        EntityFramework.Utilities library, which copies the rows with
        SqlBulkCopy. This does the same thing using the EF Core model to find
        the table and column mappings.

        Reason: Bulk insert on .NET Core without a paid library.
    */

    /// <summary>
    /// Inserts entities with <see cref="SqlBulkCopy"/>. This bypasses EF
    /// change tracking, save hooks and validation, the same as the WebForms
    /// bulk insert, and does not set the identity values on the entities.
    /// </summary>
    internal static class SqlBulkInsertHelper
    {
        #region Fields

        /// <summary>
        /// The smallest command timeout used for a bulk insert, in seconds.
        /// </summary>
        private const int MinimumTimeoutSeconds = 300;

        /// <summary>
        /// The number of rows buffered in memory and sent to the server at a time.
        /// </summary>
        private const int RowsPerChunk = 10000;

        #endregion

        #region Methods

        /// <summary>
        /// Inserts the records into the table mapped to <typeparamref name="T"/>.
        /// The command timeout is the context's timeout or 5 minutes, whichever
        /// is longer.
        /// </summary>
        /// <typeparam name="T">The entity type, which must be mapped in the context's model.</typeparam>
        /// <param name="context">The context whose connection, transaction and model are used.</param>
        /// <param name="records">The records to insert.</param>
        public static void BulkInsert<T>( Microsoft.EntityFrameworkCore.DbContext context, IEnumerable<T> records )
            where T : class
        {
            var timeoutSeconds = Math.Max( context.Database.GetCommandTimeout() ?? 0, MinimumTimeoutSeconds );

            BulkInsert( context, records, timeoutSeconds );
        }

        /// <summary>
        /// Inserts the records into the table mapped to <typeparamref name="T"/>.
        /// </summary>
        /// <typeparam name="T">The entity type, which must be mapped in the context's model.</typeparam>
        /// <param name="context">The context whose connection, transaction and model are used.</param>
        /// <param name="records">The records to insert.</param>
        /// <param name="timeoutSeconds">The command timeout in seconds.</param>
        public static void BulkInsert<T>( Microsoft.EntityFrameworkCore.DbContext context, IEnumerable<T> records, int timeoutSeconds )
            where T : class
        {
            var entityType = context.Model.FindEntityType( typeof( T ) )
                ?? throw new InvalidOperationException( $"The type '{typeof( T ).FullName}' is not an entity type in the model." );

            var columns = GetInsertColumns( entityType );
            var destinationTableName = GetDestinationTableName( entityType );

            if ( !( context.Database.GetDbConnection() is SqlConnection connection ) )
            {
                throw new NotSupportedException( "Bulk insert requires a SQL Server connection." );
            }

            var transaction = context.Database.CurrentTransaction?.GetDbTransaction() as SqlTransaction;
            var shouldCloseConnection = connection.State != System.Data.ConnectionState.Open;

            if ( shouldCloseConnection )
            {
                connection.Open();
            }

            try
            {
                using ( var bulkCopy = new SqlBulkCopy( connection, SqlBulkCopyOptions.CheckConstraints, transaction ) )
                {
                    bulkCopy.DestinationTableName = destinationTableName;
                    bulkCopy.BulkCopyTimeout = timeoutSeconds;

                    foreach ( var column in columns )
                    {
                        bulkCopy.ColumnMappings.Add( column.ColumnName, column.ColumnName );
                    }

                    // Send the rows in chunks so a large insert does not need
                    // every row in one DataTable.
                    foreach ( var chunk in Chunk( records, RowsPerChunk ) )
                    {
                        using ( var table = CreateDataTable( columns, chunk ) )
                        {
                            bulkCopy.WriteToServer( table );
                        }
                    }
                }
            }
            finally
            {
                if ( shouldCloseConnection )
                {
                    connection.Close();
                }
            }
        }

        /// <summary>
        /// Gets the bracketed, schema qualified name of the table the entity
        /// type is mapped to.
        /// </summary>
        /// <param name="entityType">The entity type.</param>
        /// <returns>The destination table name.</returns>
        private static string GetDestinationTableName( IEntityType entityType )
        {
            var schema = entityType.GetSchema() ?? entityType.Model.GetDefaultSchema() ?? "dbo";

            return $"[{schema}].[{entityType.GetTableName()}]";
        }

        /// <summary>
        /// Gets the columns that a bulk insert writes. Identity and computed
        /// columns are skipped because SQL Server sets them.
        /// </summary>
        /// <param name="entityType">The entity type.</param>
        /// <returns>The columns to write.</returns>
        private static List<BulkInsertColumn> GetInsertColumns( IEntityType entityType )
        {
            var tableName = entityType.GetTableName();

            if ( tableName == null )
            {
                throw new NotSupportedException( $"The entity type '{entityType.DisplayName()}' is not mapped to a table." );
            }

            // An entity split across more than one table (table per type) can
            // not be written with a single bulk copy.
            if ( entityType.GetTableMappings().Count() > 1 )
            {
                throw new NotSupportedException( $"Bulk insert does not support the entity type '{entityType.DisplayName()}' because it is mapped to more than one table." );
            }

            var storeObject = StoreObjectIdentifier.Table( tableName, entityType.GetSchema() );
            var columns = new List<BulkInsertColumn>();

            foreach ( var property in entityType.GetProperties() )
            {
                var columnName = property.GetColumnName( storeObject );

                if ( columnName == null )
                {
                    continue;
                }

                var isIdentity = property.GetValueGenerationStrategy( storeObject ) == SqlServerValueGenerationStrategy.IdentityColumn;
                var isComputed = property.GetComputedColumnSql( storeObject ) != null
                    || property.ValueGenerated == ValueGenerated.OnAddOrUpdate;

                if ( isIdentity || isComputed )
                {
                    continue;
                }

                var converter = property.GetTypeMapping().Converter;
                var providerType = converter?.ProviderClrType ?? property.ClrType;

                columns.Add( new BulkInsertColumn
                {
                    ColumnName = columnName,
                    Property = property,
                    Converter = converter,
                    DataType = Nullable.GetUnderlyingType( providerType ) ?? providerType
                } );
            }

            return columns;
        }

        /// <summary>
        /// Creates a table of the column values for the records.
        /// </summary>
        /// <typeparam name="T">The entity type.</typeparam>
        /// <param name="columns">The columns to write.</param>
        /// <param name="records">The records.</param>
        /// <returns>The table of values.</returns>
        private static DataTable CreateDataTable<T>( List<BulkInsertColumn> columns, List<T> records )
        {
            var table = new DataTable();

            foreach ( var column in columns )
            {
                // Spatial values are rejected in GetColumnValue, so the column
                // is only ever empty and its type does not matter.
                var dataType = typeof( NetTopologySuite.Geometries.Geometry ).IsAssignableFrom( column.DataType )
                    ? typeof( object )
                    : column.DataType;

                table.Columns.Add( column.ColumnName, dataType );
            }

            foreach ( var record in records )
            {
                var row = table.NewRow();

                for ( var i = 0; i < columns.Count; i++ )
                {
                    row[i] = GetColumnValue( columns[i], record );
                }

                table.Rows.Add( row );
            }

            return table;
        }

        /// <summary>
        /// Gets the value to write for a column, converted to the type stored
        /// in the database.
        /// </summary>
        /// <param name="column">The column.</param>
        /// <param name="record">The record.</param>
        /// <returns>The value, or <see cref="DBNull.Value"/> for null.</returns>
        private static object GetColumnValue( BulkInsertColumn column, object record )
        {
            // A shadow property has no value on the entity, so it is written
            // as null. A required shadow column makes the insert fail rather
            // than writing a wrong value.
            var value = column.Property.PropertyInfo?.GetValue( record )
                ?? column.Property.FieldInfo?.GetValue( record );

            if ( value != null && column.Converter != null )
            {
                value = column.Converter.ConvertToProvider( value );
            }

            if ( value is NetTopologySuite.Geometries.Geometry )
            {
                // The WebForms bulk insert does not write spatial values either.
                throw new NotSupportedException( $"Bulk insert does not support the spatial column '{column.ColumnName}'." );
            }

            return value ?? DBNull.Value;
        }

        /// <summary>
        /// Splits the records into lists of at most <paramref name="size"/> items.
        /// </summary>
        /// <typeparam name="T">The item type.</typeparam>
        /// <param name="records">The records.</param>
        /// <param name="size">The largest number of items in a list.</param>
        /// <returns>The lists of records.</returns>
        private static IEnumerable<List<T>> Chunk<T>( IEnumerable<T> records, int size )
        {
            var chunk = new List<T>( size );

            foreach ( var record in records )
            {
                chunk.Add( record );

                if ( chunk.Count == size )
                {
                    yield return chunk;
                    chunk = new List<T>( size );
                }
            }

            if ( chunk.Count > 0 )
            {
                yield return chunk;
            }
        }

        #endregion

        #region Support Classes

        /// <summary>
        /// A column written by a bulk insert.
        /// </summary>
        private class BulkInsertColumn
        {
            /// <summary>
            /// Gets or sets the column name in the database.
            /// </summary>
            public string ColumnName { get; set; }

            /// <summary>
            /// Gets or sets the entity property the value is read from.
            /// </summary>
            public IProperty Property { get; set; }

            /// <summary>
            /// Gets or sets the converter from the property value to the stored
            /// value, or <c>null</c> when the value is stored as is.
            /// </summary>
            public Microsoft.EntityFrameworkCore.Storage.ValueConversion.ValueConverter Converter { get; set; }

            /// <summary>
            /// Gets or sets the non-nullable type of the stored value.
            /// </summary>
            public Type DataType { get; set; }
        }

        #endregion
    }
}
#endif
