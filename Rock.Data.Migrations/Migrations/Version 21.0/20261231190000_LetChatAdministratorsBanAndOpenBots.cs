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
using Rock.Security;

namespace Rock.Data.Migrations;

/// <summary>
/// Lets Chat Administrators open the Chat Bots page and ban a person from chat, though they are not
/// staff. Until now both led them to a page of Rock's own that refused them.
/// </summary>
/// <remarks>
/// A ban is saved on a page of its own under Chat Reports, not on the Group Viewer's. That one also
/// shows a member's notes and donations, which nobody needs who bans. The new page is opened by whoever
/// may open Chat Reports. Its block edits any group's members for whoever holds Edit on the page, so
/// Edit stays with Rock administrators whatever is set above it, and Chat Administrators ban through
/// their right on the Chat Ban List alone, to manage its members. That block also shows a member's
/// contact details, writes to them and moves them to another group, all of which is off on this page,
/// since chat hides how to reach a person from everybody in it. Each rule only allows, so everybody
/// else is judged by the rules above it as before. An organization that has set rules of its own there
/// for the same action keeps those, and one that removed Chat Reports gets no page.
/// </remarks>
[SqlMigration( 20261231190000, "21.0" )]
internal class LetChatAdministratorsBanAndOpenBots : Migration
{
    private const string FullWidthLayoutGuid = "D65F783D-87A9-4CC9-8110-E83466A0EADB";

    private const string RockRmsSiteGuid = "C2D29296-6A87-47A9-A753-EE4E9159C4C4";

    private const string RouteGuid = "B5D0A9E3-6C17-4E82-8F4B-90A3D7C1E256";

    private const string BlockGuid = "3F9B2C68-A1E4-4D07-B3C5-68E0F7D21A94";

    /// <summary>
    /// Applies the upgrade.
    /// </summary>
    public override void Up()
    {
        AllowChatAdministrators( "Rock.Model.Page", "Page", Rock.SystemGuid.Page.CHAT_BOTS, Authorization.VIEW, "6A1D8E47-2B90-4C5F-9E73-D4F80B6C1A52" );
        AllowChatAdministrators( "Rock.Model.Group", "Group", Rock.SystemGuid.Group.GROUP_CHAT_BAN_LIST, Authorization.MANAGE_MEMBERS, "C2E7F051-8D3A-46B9-A014-5B9E6D27F8C3" );
        AddBanPage();
    }

    /// <summary>
    /// Adds the page that bans a person, unless it is there or Chat Reports is not.
    /// </summary>
    private void AddBanPage()
    {
        var isWanted = SqlScalar( $@"
SELECT 1 FROM [Page] WHERE [Guid] = '{Rock.SystemGuid.Page.CHAT_REPORTS}'
    AND NOT EXISTS (SELECT 1 FROM [Page] WHERE [Guid] = '{Rock.SystemGuid.Page.CHAT_BAN}')" ) != null;

        if ( !isWanted )
        {
            return;
        }

        RockMigrationHelper.AddPage( true, Rock.SystemGuid.Page.CHAT_REPORTS, FullWidthLayoutGuid, "Ban from Chat", "Puts a reported person on the Chat Ban List.", Rock.SystemGuid.Page.CHAT_BAN, "ti ti-ban" );
        RockMigrationHelper.AddOrUpdatePageRoute( Rock.SystemGuid.Page.CHAT_BAN, "communications/chat-ban", RouteGuid );
        RockMigrationHelper.AddBlock( true, Rock.SystemGuid.Page.CHAT_BAN.AsGuid(), null, RockRmsSiteGuid.AsGuid(), Rock.SystemGuid.BlockType.GROUPS_GROUP_MEMBER_DETAIL.AsGuid(), "Group Member Detail", "Main", "", "", 0, BlockGuid );

        TurnOffAllButTheBan();

        // Reached from a report's case, never from a menu.
        Sql( $"UPDATE [Page] SET [DisplayInNavWhen] = {( int ) DisplayInNavWhen.Never} WHERE [Guid] = '{Rock.SystemGuid.Page.CHAT_BAN}'" );

        RockMigrationHelper.AddSecurityAuthForPage( Rock.SystemGuid.Page.CHAT_BAN, 0, Authorization.EDIT, true, Rock.SystemGuid.Group.GROUP_ADMINISTRATORS, ( int ) SpecialRole.None, "0D84B6F2-39C1-4A7E-85D6-E1B7C4A9F038" );
        RockMigrationHelper.AddSecurityAuthForPage( Rock.SystemGuid.Page.CHAT_BAN, 1, Authorization.EDIT, false, null, ( int ) SpecialRole.AllUsers, "94E3A7D5-F06B-4182-BC9A-2D7F5E81C06B" );
    }

    /// <summary>
    /// Sets the page's block to do no more than a ban needs, where the block left alone does all it can. Each
    /// setting is stated whole first, since a value for one Rock does not hold yet would be dropped unsaid.
    /// </summary>
    private void TurnOffAllButTheBan()
    {
        SetOnBanBlock( "Show Move To Group Button", "ShowMoveToOtherGroup", "Whether the button for moving this member to another group is shown.", 1, "True", "260A458D-BC35-4A36-B966-172870AFB24B", "False" );
        SetOnBanBlock( "Hide Requirements", "AreRequirementsPubliclyHidden", "Whether this member's requirement status alerts, and the option to refresh them, are hidden.", 2, "False", "924FFC5A-FF18-4EC1-ADE6-E5E9BCD3EBA4", "True" );
        SetOnBanBlock( "Enable Communications", "EnableCommunications", "Whether quick communications can be sent from this block.", 6, "True", "9C78478B-A1D9-4F62-BB36-EB9F32AA3035", "False" );
        SetOnBanBlock( "Enable SMS", "EnableSMS", "Whether SMS is offered as a communication option, when the recipient has a messaging-enabled number. Email is the only option otherwise.", 7, "True", "D657F24D-565F-4F19-B6D8-CB0D9A3F3121", "False" );
        SetOnBanBlock( "Allow Sending From Other Email Addresses", "AllowSelectingFrom", "Whether the email 'From' address can be changed. When disabled, messages are sent from the logged-in person's email address.", 9, "True", "65FCFD8F-0BD9-4285-AC2B-6CCB6654EC20", "False" );
    }

    /// <summary>
    /// Sets one yes or no setting of the Group Member Detail block on the page that bans.
    /// </summary>
    /// <param name="name">The setting's name, as the block declares it.</param>
    /// <param name="key">Its key.</param>
    /// <param name="description">Its description.</param>
    /// <param name="order">Its place among the block's settings.</param>
    /// <param name="defaultValue">What every other page's block has unless it is set.</param>
    /// <param name="guid">The setting's guid.</param>
    /// <param name="value">What it is on this page.</param>
    private void SetOnBanBlock( string name, string key, string description, int order, string defaultValue, string guid, string value )
    {
        RockMigrationHelper.AddOrUpdateBlockTypeAttribute( Rock.SystemGuid.BlockType.GROUPS_GROUP_MEMBER_DETAIL, Rock.SystemGuid.FieldType.BOOLEAN, name, key, name, description, order, defaultValue, guid );
        RockMigrationHelper.AddBlockAttributeValue( BlockGuid, guid, value );
    }

    /// <summary>
    /// Allows Chat Administrators one action on one thing, unless it already has a rule there for it.
    /// </summary>
    /// <param name="entityType">The kind of thing, by its entity type's name.</param>
    /// <param name="table">The table it is in.</param>
    /// <param name="guid">Its guid.</param>
    /// <param name="action">The action, such as View.</param>
    /// <param name="ruleGuid">The guid of the rule.</param>
    private void AllowChatAdministrators( string entityType, string table, string guid, string action, string ruleGuid )
    {
        Sql( $@"
DECLARE @EntityTypeId int = (SELECT [Id] FROM [EntityType] WHERE [Name] = '{entityType}');
DECLARE @EntityId int = (SELECT [Id] FROM [{table}] WHERE [Guid] = '{guid}');
DECLARE @ChatAdministratorsId int = (SELECT [Id] FROM [Group] WHERE [Guid] = '{Rock.SystemGuid.Group.GROUP_CHAT_ADMINISTRATORS}');

IF @EntityId IS NOT NULL AND @ChatAdministratorsId IS NOT NULL
    AND NOT EXISTS (SELECT 1 FROM [Auth] WHERE [EntityTypeId] = @EntityTypeId AND [EntityId] = @EntityId AND [Action] = '{action}')
BEGIN
    INSERT INTO [Auth] ([EntityTypeId], [EntityId], [Order], [Action], [AllowOrDeny], [SpecialRole], [GroupId], [Guid])
    VALUES (@EntityTypeId, @EntityId, 0, '{action}', 'A', {( int ) SpecialRole.None}, @ChatAdministratorsId, '{ruleGuid}');
END" );
    }
}
