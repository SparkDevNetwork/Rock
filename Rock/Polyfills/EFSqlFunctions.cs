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

namespace Rock;

/// <summary>
/// SQL Server functions that EF Core can translate in LINQ queries but does
/// not provide itself. These replace the EF6 <c>SqlFunctions</c> methods that
/// Rock uses. Each method is mapped with <c>HasDbFunction</c> in
/// <see cref="Rock.Data.RockContext"/> and only works inside a LINQ query.
/// </summary>
internal class EFSqlFunctions
{
    /// <summary>
    /// Translates to the SQL Server <c>CHECKSUM( value )</c> function, cast to
    /// <c>nvarchar(max)</c>, which matches how the computed
    /// <c>AttributeValue.ValueChecksum</c> and <c>Attribute.DefaultValueChecksum</c>
    /// columns are built so their indexes can be used.
    /// </summary>
    /// <remarks>
    /// <para>
    /// This returns <see cref="int"/>, not <c>int?</c>, because <c>CHECKSUM</c>
    /// never returns <c>NULL</c>. The SQL Server documentation gives the return
    /// type as <c>int</c>. The EF6 <c>SqlFunctions.Checksum</c> returns <c>int?</c>
    /// only because every EF6 <c>SqlFunctions</c> method does, even
    /// <c>GetDate()</c>. SQL Server's own result set metadata reports
    /// <c>CHECKSUM( ... )</c> as nullable too, but it does the same for
    /// <c>CAST( 1 AS int ) + 1</c>, so that flag is not specific to this function.
    /// </para>
    /// <para>
    /// A <c>NULL</c> input does not give a <c>NULL</c> result. It hashes to
    /// 2147483647, the same value as every other <c>NULL</c>. These cases were
    /// tested on SQL Server 2025 and none returned <c>NULL</c>:
    /// </para>
    /// <list type="bullet">
    /// <item><description>A <c>NULL</c> of type <c>nvarchar(max)</c>, <c>int</c>,
    /// <c>varbinary(max)</c> or <c>uniqueidentifier</c> returns 2147483647. An
    /// untyped <c>NULL</c> literal is a compile error (8116), not a <c>NULL</c> result.</description></item>
    /// <item><description>An arithmetic overflow or a divide by zero inside the
    /// argument raises an error with the default settings. With
    /// <c>ANSI_WARNINGS</c> and <c>ARITHABORT</c> off, the argument becomes
    /// <c>NULL</c> and <c>CHECKSUM</c> returns 2147483647.</description></item>
    /// <item><description>A scalar subquery that returns no rows, such as
    /// <c>CHECKSUM( ( SELECT TOP 1 [Value] FROM [AttributeValue] WHERE [Id] = 0 ) )</c>,
    /// is a typed <c>NULL</c> and returns 2147483647.</description></item>
    /// </list>
    /// <para>
    /// Because of this, a <c>NULL</c> argument matches every row whose value is
    /// <c>NULL</c> (in the subquery test it matched the 26 <c>AttributeValue</c>
    /// rows with a <c>NULL</c> <c>Value</c>). The documentation also notes that
    /// <c>CHECKSUM</c> ignores dashes and trailing spaces and can collide, so
    /// always pair a checksum comparison with the real value comparison, the
    /// way <see cref="Rock.Data.AttributeValueExpressionVisitor"/> does. The
    /// checksum only narrows the rows so an index can be used.
    /// </para>
    /// </remarks>
    /// <param name="value">The value to hash.</param>
    /// <returns>The checksum of <paramref name="value"/>.</returns>
    /// <exception cref="NotImplementedException">Always, if called outside a LINQ query.</exception>
    internal static int Checksum( string value )
    {
        throw new NotImplementedException();
    }
}
#endif
