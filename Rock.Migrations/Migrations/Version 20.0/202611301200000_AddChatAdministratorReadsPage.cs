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
namespace Rock.Migrations
{
    using Rock.Model;
    using Rock.Security;

    /// <summary>
    /// Adds the Chat Administrator Reads page beside Chat Configuration, with its block, its route
    /// and the rules for who may open it: Rock administrators and Chat Administrators, nobody else.
    /// </summary>
    public partial class AddChatAdministratorReadsPage : Rock.Migrations.RockMigration
    {
        private const string BlockEntityTypeGuid = "91ECBBE7-E635-406A-A8F0-9963B03F4222";

        private const string BlockTypeGuid = "8330F6E2-FAFC-4EA9-BC33-B3BA41D17C0A";

        private const string PageRouteGuid = "2570A2F6-1EA3-43ED-A657-7C633B880E0C";

        private const string BlockGuid = "7371A3A0-80B4-4AAB-8563-C7E89B8BF7FD";

        private const string FullWidthLayoutGuid = "D65F783D-87A9-4CC9-8110-E83466A0EADB";

        private const string RockRmsSiteGuid = "C2D29296-6A87-47A9-A753-EE4E9159C4C4";

        private const string ChatConfigurationPageGuid = "03FA9A18-545E-4158-AEA8-2C78AE582C50";

        /// <summary>
        /// Operations to be performed during the upgrade process.
        /// </summary>
        public override void Up()
        {
            // Rock registers a block type when it starts, but the block below needs one to name now.
            RockMigrationHelper.UpdateEntityType( "Rock.Blocks.Communication.Chat.ChatAdministratorReads", "Chat Administrator Reads", "Rock.Blocks.Communication.Chat.ChatAdministratorReads, Rock.Blocks, Version=20.0.2.0, Culture=neutral, PublicKeyToken=null", false, false, BlockEntityTypeGuid );
            RockMigrationHelper.AddOrUpdateEntityBlockType( "Chat Administrator Reads", "Lists each time a Chat Administrator opened a private chat channel they were not in, as the chat platform recorded it.", "Rock.Blocks.Communication.Chat.ChatAdministratorReads", "Communication > Chat", BlockTypeGuid );

            RockMigrationHelper.AddPage( true, Rock.SystemGuid.Page.COMMUNICATIONS_ROCK_SETTINGS, FullWidthLayoutGuid, "Chat Administrator Reads", "Each time a Chat Administrator opened a private chat channel they were not in.", Rock.SystemGuid.Page.CHAT_ADMINISTRATOR_READS, "ti ti-eye", ChatConfigurationPageGuid );
            RockMigrationHelper.AddOrUpdatePageRoute( Rock.SystemGuid.Page.CHAT_ADMINISTRATOR_READS, "communications/chat-administrator-reads", PageRouteGuid );
            RockMigrationHelper.AddBlock( true, Rock.SystemGuid.Page.CHAT_ADMINISTRATOR_READS.AsGuid(), null, RockRmsSiteGuid.AsGuid(), BlockTypeGuid.AsGuid(), "Chat Administrator Reads", "Main", @"", @"", 0, BlockGuid );

            // The first rule that matches wins, so the closing deny keeps out anyone a page above
            // this one lets in, Admin Tools' grants to Communication and Web Administration included.
            RockMigrationHelper.AddSecurityAuthForPage( Rock.SystemGuid.Page.CHAT_ADMINISTRATOR_READS, 0, Authorization.VIEW, true, Rock.SystemGuid.Group.GROUP_ADMINISTRATORS, ( int ) SpecialRole.None, "55E53289-B5AA-4E61-AC02-2082175FD311" );
            RockMigrationHelper.AddSecurityAuthForPage( Rock.SystemGuid.Page.CHAT_ADMINISTRATOR_READS, 1, Authorization.VIEW, true, Rock.SystemGuid.Group.GROUP_CHAT_ADMINISTRATORS, ( int ) SpecialRole.None, "61B01FC6-F762-4A70-8C52-4DA03998DB55" );
            RockMigrationHelper.AddSecurityAuthForPage( Rock.SystemGuid.Page.CHAT_ADMINISTRATOR_READS, 2, Authorization.VIEW, false, null, ( int ) SpecialRole.AllUsers, "2C6E3416-F13B-4870-AB1C-0FFFC7AA02C2" );

            // Edit and Administrate are closed here too: Rock's block action endpoint accepts either
            // in place of View, and both would otherwise come down from the pages above.
            RockMigrationHelper.AddSecurityAuthForPage( Rock.SystemGuid.Page.CHAT_ADMINISTRATOR_READS, 0, Authorization.EDIT, true, Rock.SystemGuid.Group.GROUP_ADMINISTRATORS, ( int ) SpecialRole.None, "1F6A88A7-6275-4CE9-A36E-E07DC539139F" );
            RockMigrationHelper.AddSecurityAuthForPage( Rock.SystemGuid.Page.CHAT_ADMINISTRATOR_READS, 1, Authorization.EDIT, false, null, ( int ) SpecialRole.AllUsers, "D90B36BF-5EB7-4DD9-93E5-BD1634298A71" );
            RockMigrationHelper.AddSecurityAuthForPage( Rock.SystemGuid.Page.CHAT_ADMINISTRATOR_READS, 0, Authorization.ADMINISTRATE, true, Rock.SystemGuid.Group.GROUP_ADMINISTRATORS, ( int ) SpecialRole.None, "150175F1-FB54-4221-8AEC-AF5635B58323" );
            RockMigrationHelper.AddSecurityAuthForPage( Rock.SystemGuid.Page.CHAT_ADMINISTRATOR_READS, 1, Authorization.ADMINISTRATE, false, null, ( int ) SpecialRole.AllUsers, "9BF6BFB4-1049-4527-91CD-6FC1436F1DFD" );
        }

        /// <summary>
        /// Operations to be performed during the downgrade process.
        /// </summary>
        public override void Down()
        {
            RockMigrationHelper.DeleteSecurityAuthForPage( Rock.SystemGuid.Page.CHAT_ADMINISTRATOR_READS );
            RockMigrationHelper.DeleteBlock( BlockGuid );

            // The page's route goes with it.
            RockMigrationHelper.DeletePage( Rock.SystemGuid.Page.CHAT_ADMINISTRATOR_READS );
            RockMigrationHelper.DeleteBlockType( BlockTypeGuid );
        }
    }
}
