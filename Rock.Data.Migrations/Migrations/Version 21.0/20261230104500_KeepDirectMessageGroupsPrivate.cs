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
using Rock.Model;

namespace Rock.Data.Migrations;

/// <summary>
/// Lets only Rock administrators view and edit the groups that hold chat's private conversations, and
/// manage who is in them.
/// A new group is open to the church's staff unless something above it says otherwise, so a person's
/// history told staff who has a conversation, and the group itself with whom.
/// </summary>
/// <remarks>
/// The rules go on the parent group, which every conversation inherits from. The people in a
/// conversation still see its group, through their role in it. Staff who may manage the members of
/// every group could otherwise add themselves to a conversation and read it. An organization that has
/// already set rules of its own there for one of the three keeps those.
/// </remarks>
[SqlMigration( 20261230104500, "21.0" )]
internal class KeepDirectMessageGroupsPrivate : Migration
{
    /// <summary>
    /// Applies the upgrade.
    /// </summary>
    public override void Up()
    {
        KeepToAdministrators( Security.Authorization.VIEW, "5D3B1F0E-6E0C-4B5B-9C55-0F4B7C1E8A21", "A7E2C9D4-3F51-4C0A-8B7E-6D2F9A10C3B8" );
        KeepToAdministrators( Security.Authorization.EDIT, "1C8F6A3D-92B7-4E1F-A4D6-7B05E3C2F914", "E46B0D57-C813-4A29-9F3E-25D8B1A7604C" );
        KeepToAdministrators( Security.Authorization.MANAGE_MEMBERS, "83D5A2F6-0B9C-4D7E-B1A8-4E6C90F2D735", "F19C7E48-65AD-4B32-8D0F-A37B52E8C601" );
    }

    /// <summary>
    /// Allows one action to Rock administrators and denies it to everybody else, unless it already
    /// has a rule there.
    /// </summary>
    /// <param name="action">The action, such as View.</param>
    /// <param name="allowGuid">The guid of the rule that allows it to administrators.</param>
    /// <param name="denyGuid">The guid of the rule that denies it to everybody else.</param>
    private void KeepToAdministrators( string action, string allowGuid, string denyGuid )
    {
        Sql( $@"
DECLARE @EntityTypeId int = (SELECT [Id] FROM [EntityType] WHERE [Name] = 'Rock.Model.Group');
DECLARE @GroupId int = (SELECT [Id] FROM [Group] WHERE [Guid] = '{Rock.SystemGuid.Group.GROUP_CHAT_DIRECT_MESSAGES}');
DECLARE @AdministratorsId int = (SELECT [Id] FROM [Group] WHERE [Guid] = '{Rock.SystemGuid.Group.GROUP_ADMINISTRATORS}');

IF @GroupId IS NOT NULL AND @AdministratorsId IS NOT NULL
    AND NOT EXISTS (SELECT 1 FROM [Auth] WHERE [EntityTypeId] = @EntityTypeId AND [EntityId] = @GroupId AND [Action] = '{action}')
BEGIN
    INSERT INTO [Auth] ([EntityTypeId], [EntityId], [Order], [Action], [AllowOrDeny], [SpecialRole], [GroupId], [Guid])
    VALUES (@EntityTypeId, @GroupId, 0, '{action}', 'A', {( int ) SpecialRole.None}, @AdministratorsId, '{allowGuid}'),
        (@EntityTypeId, @GroupId, 1, '{action}', 'D', {( int ) SpecialRole.AllUsers}, NULL, '{denyGuid}');
END" );
    }
}
