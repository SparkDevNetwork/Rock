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
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Linq;
using System.Reflection;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;

namespace Rock;

/// <summary>
/// Adds the EF6 raw SQL methods that EF Core no longer has, so code shared
/// with .NET Framework runs the same SQL on both.
/// </summary>
public static class DatabaseFacadeExtensions
{
    /// <summary>
    /// Runs a raw SQL query and reads each row into a <typeparamref name="T"/>.
    /// Simple types are read from the first column. Any other type gets each
    /// column whose name matches a public property, ignoring case. Properties
    /// without a column keep their default value. The results are not tracked.
    /// </summary>
    /// <typeparam name="T">The result type.</typeparam>
    /// <param name="database">The database to query.</param>
    /// <param name="query">The SQL query. It may use {0} style placeholders when <paramref name="parameters"/> has plain values.</param>
    /// <param name="parameters">The <see cref="DbParameter"/> objects or plain values to send with the query.</param>
    /// <returns>The results. The query runs each time they are enumerated.</returns>
    public static IEnumerable<T> SqlQuery<T>( this DatabaseFacade database, string query, params object[] parameters )
    {
        /*
            12/16/26 - CLAUDE

            EF Core's own SqlQueryRaw is not used here because it is stricter
            than EF6. It rejects result types with navigation properties, such
            as FinancialAccount, results that do not have a column for every
            property, and First() on a column without a name.

            Reason: Explain why this is not a call to SqlQueryRaw.
        */
        using var command = CreateCommand( database, query, parameters );

        // Opening and closing through EF, instead of on the connection
        // itself, leaves the connection open if EF is also using it.
        database.OpenConnection();

        try
        {
            using var reader = command.ExecuteReader();

            if ( IsScalarType( typeof( T ) ) )
            {
                while ( reader.Read() )
                {
                    yield return ( T ) ReadValue( reader, 0, typeof( T ) );
                }

                yield break;
            }

            var columnProperties = GetColumnProperties( reader, typeof( T ) );

            while ( reader.Read() )
            {
                var item = Activator.CreateInstance<T>();

                for ( int i = 0; i < columnProperties.Length; i++ )
                {
                    var property = columnProperties[i];

                    if ( property != null )
                    {
                        property.SetValue( item, ReadValue( reader, i, property.PropertyType ) );
                    }
                }

                yield return item;
            }
        }
        finally
        {
            database.CloseConnection();
        }
    }

    /// <summary>
    /// Creates the command for <see cref="SqlQuery{T}"/>.
    /// </summary>
    /// <param name="database">The database to query.</param>
    /// <param name="query">The SQL query.</param>
    /// <param name="parameters">The parameters or plain values passed by the caller.</param>
    /// <returns>The command, ready to execute.</returns>
    private static DbCommand CreateCommand( DatabaseFacade database, string query, object[] parameters )
    {
        var command = database.GetDbConnection().CreateCommand();

        command.CommandText = query;
        command.CommandType = CommandType.Text;

        /*
            12/2/26 - CLAUDE

            EF6's Database.SqlQuery runs in the context's open transaction
            and uses the context's command timeout. A command created from
            the connection gets neither: SqlClient refuses to run it while
            the connection has a pending transaction, and it times out
            after SqlClient's 30 second default.

            Reason: Match EF6's SqlQuery transaction and timeout behavior.
        */
        command.Transaction = database.CurrentTransaction?.GetDbTransaction();

        var commandTimeout = database.GetCommandTimeout();
        if ( commandTimeout.HasValue )
        {
            command.CommandTimeout = commandTimeout.Value;
        }

        if ( parameters == null || parameters.Length == 0 )
        {
            return command;
        }

        var providerParameters = parameters.Select( ToProviderParameter ).ToArray();

        // Like EF6, only treat the SQL as a format string when there are
        // plain values to put in it. SQL that uses named parameters may
        // contain braces that must be left alone.
        if ( providerParameters.Any( p => !( p is DbParameter ) ) )
        {
            var placeholders = new object[providerParameters.Length];

            for ( int i = 0; i < providerParameters.Length; i++ )
            {
                if ( !( providerParameters[i] is DbParameter parameter ) )
                {
                    parameter = command.CreateParameter();
                    parameter.ParameterName = $"@p{i}";
                    parameter.Value = providerParameters[i] ?? DBNull.Value;
                    providerParameters[i] = parameter;
                }

                placeholders[i] = parameter.ParameterName;
            }

            command.CommandText = string.Format( query, placeholders );
        }

        command.Parameters.AddRange( providerParameters );

        return command;
    }

    /// <summary>
    /// Gets the property that each column of the results is read into.
    /// </summary>
    /// <param name="reader">The reader for the results.</param>
    /// <param name="type">The result type.</param>
    /// <returns>One item per column, which is <c>null</c> if the type has no property for it.</returns>
    private static PropertyInfo[] GetColumnProperties( DbDataReader reader, Type type )
    {
        var properties = new Dictionary<string, PropertyInfo>( StringComparer.OrdinalIgnoreCase );

        // Walk up from the type itself so that a property hidden with "new"
        // is skipped. Getting each property from the type that declares it
        // also makes the private setters of base types available.
        for ( var declaringType = type; declaringType != null; declaringType = declaringType.BaseType )
        {
            foreach ( var property in declaringType.GetProperties( BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Public ) )
            {
                if ( property.CanWrite && property.GetIndexParameters().Length == 0 )
                {
                    properties.TryAdd( property.Name, property );
                }
            }
        }

        return Enumerable.Range( 0, reader.FieldCount )
            .Select( i => properties.GetValueOrDefault( reader.GetName( i ) ) )
            .ToArray();
    }

    /// <summary>
    /// Determines whether <see cref="SqlQuery{T}"/> reads the type from the
    /// first column instead of mapping columns to properties. These are the
    /// types EF6 treats as scalars: primitives, enums, <see cref="string"/>,
    /// <see cref="decimal"/>, the date and time types, <see cref="Guid"/>,
    /// byte arrays, and nullable versions of them.
    /// </summary>
    /// <param name="type">The result type.</param>
    /// <returns><c>true</c> if the type is read as a single value.</returns>
    private static bool IsScalarType( Type type )
    {
        var underlyingType = Nullable.GetUnderlyingType( type ) ?? type;

        return underlyingType.IsPrimitive
            || underlyingType.IsEnum
            || underlyingType == typeof( string )
            || underlyingType == typeof( decimal )
            || underlyingType == typeof( DateTime )
            || underlyingType == typeof( DateTimeOffset )
            || underlyingType == typeof( TimeSpan )
            || underlyingType == typeof( Guid )
            || underlyingType == typeof( byte[] );
    }

    /// <summary>
    /// Reads a column of the current row as the type it is needed in.
    /// </summary>
    /// <param name="reader">The reader, positioned on a row.</param>
    /// <param name="ordinal">The position of the column.</param>
    /// <param name="type">The type to return.</param>
    /// <returns>The converted value, or the type's default value for a database null.</returns>
    private static object ReadValue( DbDataReader reader, int ordinal, Type type )
    {
        var underlyingType = Nullable.GetUnderlyingType( type );

        if ( reader.IsDBNull( ordinal ) )
        {
            return type.IsValueType && underlyingType == null ? Activator.CreateInstance( type ) : null;
        }

        var value = reader.GetValue( ordinal );
        var targetType = underlyingType ?? type;

        if ( targetType.IsInstanceOfType( value ) )
        {
            return value;
        }

        // Reflection can't assign a number to a nullable enum, so it has
        // to be turned into the enum value first.
        if ( targetType.IsEnum )
        {
            return Enum.ToObject( targetType, value );
        }

        return Convert.ChangeType( value, targetType );
    }

    /// <summary>
    /// Runs a raw SQL command and returns the number of rows it affected.
    /// </summary>
    /// <param name="database">The database to run the command on.</param>
    /// <param name="sql">The SQL command. It may use {0} style placeholders when <paramref name="parameters"/> has plain values.</param>
    /// <param name="parameters">The <see cref="DbParameter"/> objects or plain values to send with the command.</param>
    /// <returns>The number of rows affected.</returns>
    public static int ExecuteSqlCommand( this DatabaseFacade database, string sql, params object[] parameters )
    {
        parameters = parameters ?? Array.Empty<object>();

        var providerParameters = parameters.Select( ToProviderParameter ).ToArray();

        /*
            12/3/26 - CLAUDE

            EF Core's ExecuteSqlRaw always runs string.Format on the SQL to
            fill {0} style placeholders, so SQL containing literal braces,
            such as JSON, throws a FormatException. EF6 only formats when
            the arguments are plain values. With no arguments, or with
            DbParameter arguments that the SQL references by name, it runs
            the SQL as written. Escape the braces in those cases so the
            format step gives back the original SQL.

            Reason: Match EF6, which does not format SQL that has no placeholder values.
        */
        var hasPlaceholderValues = providerParameters.Any( p => !( p is DbParameter ) );
        var commandSql = hasPlaceholderValues ? sql : sql.Replace( "{", "{{" ).Replace( "}", "}}" );

        var result = database.ExecuteSqlRaw( commandSql, providerParameters );

        // Copy output values back so callers that read them from their own
        // parameter objects still see the results.
        for ( int i = 0; i < parameters.Length; i++ )
        {
            if ( parameters[i] is System.Data.SqlClient.SqlParameter legacyParameter
                && providerParameters[i] is Microsoft.Data.SqlClient.SqlParameter providerParameter
                && legacyParameter.Direction != ParameterDirection.Input )
            {
                legacyParameter.Value = providerParameter.Value;
            }
        }

        return result;
    }

    /// <summary>
    /// Converts a <see cref="System.Data.SqlClient.SqlParameter"/> into the
    /// equivalent <see cref="Microsoft.Data.SqlClient.SqlParameter"/>. Any other
    /// parameter is returned unchanged.
    /// </summary>
    /// <param name="parameter">The parameter passed by the caller.</param>
    /// <returns>A parameter the EF Core SQL Server provider accepts.</returns>
    private static object ToProviderParameter( object parameter )
    {
        /*
            11/16/26 - CLAUDE

            Rock code shared with WebForms builds System.Data.SqlClient
            parameters, because EF6 runs on that provider. EF Core runs on
            Microsoft.Data.SqlClient and rejects them with an
            InvalidCastException. Converting here keeps every existing
            SqlQuery and ExecuteSqlCommand caller working on .NET without
            touching each one.

            Reason: EF Core needs Microsoft.Data.SqlClient parameters.
        */
        if ( parameter is Microsoft.Data.SqlClient.SqlParameter providerParameter )
        {
            providerParameter.Value = ToProviderValue( providerParameter.Value, providerParameter.Direction );

            return providerParameter;
        }

        if ( !( parameter is System.Data.SqlClient.SqlParameter legacyParameter ) )
        {
            return parameter;
        }

        return new Microsoft.Data.SqlClient.SqlParameter
        {
            ParameterName = legacyParameter.ParameterName,
            SqlDbType = legacyParameter.SqlDbType,
            Direction = legacyParameter.Direction,
            Size = legacyParameter.Size,
            Precision = legacyParameter.Precision,
            Scale = legacyParameter.Scale,
            IsNullable = legacyParameter.IsNullable,
            TypeName = legacyParameter.TypeName,
            UdtTypeName = legacyParameter.UdtTypeName,
            Value = ToProviderValue( legacyParameter.Value, legacyParameter.Direction )
        };
    }

    /// <summary>
    /// Gets the value to send for an input parameter.
    /// </summary>
    /// <param name="value">The parameter's value.</param>
    /// <param name="direction">The parameter's direction.</param>
    /// <returns><see cref="DBNull.Value"/> for a null input value; otherwise the value.</returns>
    private static object ToProviderValue( object value, ParameterDirection direction )
    {
        /*
            12/3/26 - CLAUDE

            SqlClient treats a parameter whose value is null (rather than
            DBNull) as not supplied, and SQL Server then fails with "expects
            the parameter ..., which was not supplied". Callers such as
            InteractionService pass a C# null meaning SQL NULL, for example a
            missing IP address, so send it as DBNull.

            Reason: A null parameter value means SQL NULL, not a missing parameter.
        */
        var isInput = direction == ParameterDirection.Input || direction == ParameterDirection.InputOutput;

        return isInput && value == null ? DBNull.Value : value;
    }
}
#endif
