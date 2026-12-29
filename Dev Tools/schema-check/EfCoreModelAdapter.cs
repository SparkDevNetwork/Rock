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
using System.Linq;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;

using Rock.Data;

namespace Rock.SchemaCheck;

/*
    11/25/26 - CLAUDE

    On .NET Core RockContext is an EF Core context, so the EF6 adapter cannot
    read it. EF Core's relational model holds the same information as EF6's
    store model: the tables, views and join tables the model maps, with each
    column's store type, nullability, primary key and foreign keys. This
    adapter turns it into the same SchemaExpectedModel, using the same column
    conventions as Ef6ModelAdapter, so the mapping check compares both models
    against the database the same way.

    Reason: Run the mapping check against the EF Core model on .NET Core.
*/

/// <summary>
/// Produces the <see cref="SchemaExpectedModel"/> from EF Core's relational
/// model, the tables and columns EF Core maps <see cref="RockContext"/> to.
/// This and <c>Ef6ModelAdapter</c> on .NET Framework are the only code
/// in the schema checks that reads EF metadata.
/// </summary>
internal static class EfCoreModelAdapter
{
    /// <summary>
    /// The character and binary store types that carry a length.
    /// </summary>
    private static readonly HashSet<string> LengthTypes = new HashSet<string>
    {
        "nchar", "nvarchar", "char", "varchar", "binary", "varbinary"
    };

    /// <summary>
    /// The date and time store types that carry a fractional seconds precision.
    /// </summary>
    private static readonly HashSet<string> TimePrecisionTypes = new HashSet<string>
    {
        "datetime2", "time", "datetimeoffset"
    };

    /// <summary>
    /// Reads the expected tables, views, columns, primary keys and foreign
    /// keys from EF Core's relational model, which already resolves table
    /// names, store types, join tables and tables shared by several entity
    /// types.
    /// </summary>
    /// <param name="connectionString">A connection string EF Core can use to build the model.</param>
    /// <returns>What the model maps.</returns>
    public static SchemaExpectedModel Build( string connectionString )
    {
        using var rockContext = new RockContext( connectionString );

        // The design time model keeps every annotation, including column
        // types that conventions set. The runtime model may drop some of them.
        var relationalModel = rockContext.GetService<IDesignTimeModel>().Model.GetRelationalModel();
        var model = new SchemaExpectedModel();

        foreach ( var table in relationalModel.Tables )
        {
            var expectedTable = new SchemaExpectedTable
            {
                Schema = table.Schema ?? "dbo",
                Name = table.Name,
                PrimaryKeyColumns = table.PrimaryKey?.Columns.Select( c => c.Name ).ToList() ?? new List<string>()
            };

            expectedTable.Columns.AddRange( table.Columns.Select( ToColumn ) );

            foreach ( var constraint in table.ForeignKeyConstraints )
            {
                expectedTable.ForeignKeys.Add( new SchemaCatalogForeignKey
                {
                    Columns = constraint.Columns.Select( c => c.Name ).ToList(),
                    ReferencedTable = $"{constraint.PrincipalTable.Schema ?? "dbo"}.{constraint.PrincipalTable.Name}",
                    ReferencedColumns = constraint.PrincipalColumns.Select( c => c.Name ).ToList(),
                    IsCascadeDelete = constraint.OnDeleteAction == ReferentialAction.Cascade
                } );
            }

            model.Tables.Add( expectedTable );
        }

        // EF6 maps the AttributeValue_* views like tables, so its store model
        // lists them too. The mapping check finds them among the database's
        // views and only checks that their columns exist.
        foreach ( var view in relationalModel.Views )
        {
            var expectedView = new SchemaExpectedTable
            {
                Schema = view.Schema ?? "dbo",
                Name = view.Name
            };

            expectedView.Columns.AddRange( view.Columns.Select( ToColumn ) );

            model.Tables.Add( expectedView );
        }

        return model;
    }

    /// <summary>
    /// Converts a relational column to a column with the facets the mapping
    /// check compares, using the same conventions as the catalog reader and
    /// <c>Ef6ModelAdapter</c>.
    /// </summary>
    /// <param name="column">The relational column.</param>
    /// <returns>The expected column.</returns>
    private static SchemaCatalogColumn ToColumn( IColumnBase column )
    {
        // EF Core reports the full store type, such as "nvarchar(max)" or
        // "decimal(18,2)", so the facets are read from its arguments.
        var storeType = column.StoreType.ToLowerInvariant().Replace( " ", string.Empty );
        var argumentStart = storeType.IndexOf( '(' );
        var baseType = argumentStart < 0 ? storeType : storeType.Substring( 0, argumentStart );
        var arguments = argumentStart < 0
            ? new string[0]
            : storeType.Substring( argumentStart + 1, storeType.Length - argumentStart - 2 ).Split( ',' );

        var expectedColumn = new SchemaCatalogColumn
        {
            Name = column.Name,
            IsNullable = column.IsNullable,

            // SQL Server reports rowversion columns as timestamp.
            StoreType = baseType == "rowversion" ? "timestamp" : baseType
        };

        if ( LengthTypes.Contains( expectedColumn.StoreType ) && arguments.Length > 0 )
        {
            expectedColumn.MaxLength = arguments[0] == "max" ? -1 : int.Parse( arguments[0] );
        }
        else if ( ( expectedColumn.StoreType == "decimal" || expectedColumn.StoreType == "numeric" ) && arguments.Length > 0 )
        {
            expectedColumn.Precision = int.Parse( arguments[0] );
            expectedColumn.Scale = arguments.Length > 1 ? int.Parse( arguments[1] ) : 0;
        }
        else if ( TimePrecisionTypes.Contains( expectedColumn.StoreType ) && arguments.Length > 0 )
        {
            expectedColumn.Precision = int.Parse( arguments[0] );
        }

        return expectedColumn;
    }
}
#endif
