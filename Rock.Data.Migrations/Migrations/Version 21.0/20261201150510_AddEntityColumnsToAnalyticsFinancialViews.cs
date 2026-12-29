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
/// Adds the Id, Guid, ForeignId, ForeignGuid and ForeignKey columns that
/// Entity&lt;T&gt; maps to the AnalyticsDimFinancialAccount and
/// AnalyticsDimFinancialBatch views, so loading either entity in full no
/// longer fails. Existing columns are unchanged.
/// </summary>
[SqlMigration( 20261201150510, "21.0" )]
internal class AddEntityColumnsToAnalyticsFinancialViews : Migration
{
    /// <summary>
    /// Operations to be performed during the upgrade process.
    /// </summary>
    public override void Up()
    {
        SqlResource( "AnalyticsDimFinancialAccount" );
        SqlResource( "AnalyticsDimFinancialBatch" );
    }
}
