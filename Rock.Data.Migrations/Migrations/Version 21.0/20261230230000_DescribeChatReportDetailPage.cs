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
/// Says on the Chat Report Detail page what the page shows. An organization that wrote a description
/// of its own keeps it.
/// </summary>
[SqlMigration( 20261230230000, "21.0" )]
internal class DescribeChatReportDetailPage : Migration
{
    /// <summary>
    /// Applies the upgrade.
    /// </summary>
    public override void Up()
    {
        Sql( $@"
UPDATE [Page]
SET [Description] = 'A reported message or person, with what was reported and what was done about it.'
WHERE [Guid] = '{Rock.SystemGuid.Page.CHAT_REPORT_DETAIL}' AND [Description] = 'One chat report''s case.'" );
    }
}
