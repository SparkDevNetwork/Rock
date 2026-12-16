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

namespace Rock.Data.Migrations;

/// <summary>
/// Seeds the hidden Chat People marker and reconciles the two uses of
/// plug-in migration number 323 before the SQL runner was introduced.
/// </summary>
[SqlMigration( 20261216180000, "21.0" )]
internal class AddChatPeopleGroup : Migration
{
    /// <summary>
    /// Applies the upgrade.
    /// </summary>
    public override void Up()
    {
        // On an existing chat site, the runner imports the marker's old number
        // as the group placement fix. Run the missed procedure on that site.
        if ( ( int ) SqlScalar( $"SELECT COUNT(*) FROM [Group] WHERE [Guid] = '{SystemGuid.Group.GROUP_CHAT_PEOPLE}'" ) != 0 )
        {
            if ( ( int ) SqlScalar( "SELECT COUNT(*) FROM [PluginMigration] WHERE [PluginAssemblyName] = N'Rock' AND [MigrationNumber] = 323" ) != 0 )
            {
                new ShowInactiveGroupPlacementMembers { Connection = Connection, Transaction = Transaction }.Up();
            }

            return;
        }

        RockMigrationHelper.UpdateGroup(
            parentGroupGuid: null,
            groupTypeGuid: Rock.SystemGuid.GroupType.GROUPTYPE_APPLICATION_GROUP,
            name: "Chat People",
            description: "Marker for people who have opened chat or otherwise received a durable stamp on the chat platform. Membership is sticky and is not a security role.",
            campusGuid: null,
            order: 0,
            guid: Rock.SystemGuid.Group.GROUP_CHAT_PEOPLE,
            isSystem: true,
            isSecurityRole: false,
            isActive: true
        );

        Sql( $@"
UPDATE [Group]
SET [IsChatEnabledOverride] = 0
WHERE [Guid] = '{Rock.SystemGuid.Group.GROUP_CHAT_PEOPLE}';
" );
    }
}
