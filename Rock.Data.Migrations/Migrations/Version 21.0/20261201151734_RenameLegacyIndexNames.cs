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
namespace Rock.Data.Migrations;

/// <summary>
/// Renames 35 indexes whose names do not follow EF6 conventions, and drops
/// the plain IX_AccountId on FinancialTransactionDetail, which a wider index
/// on the same key column replaces. A church's own index that already uses
/// one of the new names is renamed to end in _custom first.
/// </summary>
[SqlMigration( 20261201151734, "21.0" )]
internal class RenameLegacyIndexNames : Migration
{
    /// <summary>
    /// Operations to be performed during the upgrade process.
    /// </summary>
    public override void Up()
    {
        SqlResource( "RenameIndexes" );
    }
}
